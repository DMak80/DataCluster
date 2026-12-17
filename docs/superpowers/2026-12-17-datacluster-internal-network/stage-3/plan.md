# План этапа 3 — развёртывание, документация и приёмка

Задача: «DataCluster: только внутренняя docker-сеть, без host-портов».
Спека: `docs/superpowers/2026-12-17-datacluster-internal-network/spec.md`, разделы 5 и 7.
Рабочее дерево: `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-datacluster-internal-network`.

## 1. Границы этапа

- Меняются только: `deploy/etcd/etcd.env.example`, `deploy/etcd/docker-compose.yml`,
  `README.md`, `AGENTS.md` и артефакт этапа в `docs/superpowers/.../stage-3/`.
- Код, тесты, `arch/` и `docker/etcdnode` не меняются. `EXPOSE 2379 2380 8080`
  в образе остаётся метаданными.
- Этапы 1–2 приняты: portalloc/PortRange/AdvertisedHost удалены из канона и кода,
  пробы работают по DNS-именам docker-сети.

## 2. Соответствие спеке и шагам

| Раздел спеки | Требование | Шаг |
|---|---|---|
| §5, env | убрать `ETCDNODE_DOCKER__PORT_RANGE__FROM/TO` и `ETCDNODE_DOCKER__ADVERTISED_HOST`; комментарии без host-портов | 4.1 |
| §5, compose | убрать `extra_hosts: host.docker.internal` и комментарий про `ProbeHost`; сеть, socket, TLS, DATA_DIR, healthcheck не менять | 4.2 |
| §5, README | убрать окно портов; «наружу портов нет»; проверки из контейнера в сети | 4.3 |
| §5, AGENTS.md | правило динамических портов — для тестового контура; прод-контур host-портов не имеет | 4.4 |
| §5, docker/etcdnode | без изменений, `EXPOSE` — метаданные | 6.2 |
| §6/§7 | Release build, юниты, prepare, интеграция, 0 skipped | 5.1–5.4 |
| §2/§7 | seed на динамических сети/DATA_DIR/compose-проекте; TLS и mTLS | 5.5–5.6 |
| §7 | `PUT /api/etcd/config {"nodes":3}`, создание `etcd-node-1..3` | 5.7 |
| §2/§7 | вывод seed, финал 3 voting healthy | 5.7 |
| §6 | отсутствие host-публикаций у seed и managed-узлов | 5.8 |
| §6 | телеметрия до удаления, полный teardown и проверка остатков | 5.9–5.10 |

## 3. Точные файлы и правки

### 3.1. `deploy/etcd/etcd.env.example`

Удалить:

- строку `ETCDNODE_DOCKER__ADVERTISED_HOST=host.docker.internal`;
- строки и комментарий:
  `ETCDNODE_DOCKER__PORT_RANGE__FROM=`, `ETCDNODE_DOCKER__PORT_RANGE__TO=`,
  «Диапазон host-портов клиентской грани managed-узлов».

Оставить без изменений: `ETCDNODE_DOCKER__HOSTS__0__*`, API-TLS, пороги,
интервалы, слепки, compose-переменные. Окружающие комментарии править только
если в них остались host-порты, окно портов или `ProbeHost`.

### 3.2. `deploy/etcd/docker-compose.yml`

Удалить блок:

```yaml
    extra_hosts:
      # Имя docker-хоста для ProbeHost/health-проб managed-узлов (агент лидера
      # ходит на http://{ProbeHost(port.Host)}:{port.Client} из контейнера).
      - "host.docker.internal:host-gateway"
```

Оставить без изменений: `environment` с `ETCDNODE_DOCKER__NETWORK`, внешняя
сеть `contour`, logging, volumes, healthcheck.

### 3.3. `README.md`

В рецепте развёртывания:

- из списка заполнения env убрать
  `окно портов managed-узлов (ETCDNODE_DOCKER__PORT_RANGE__FROM/TO)`;
- указать, что наружу портов нет, все адреса — имена в единой docker-сети;
- указать проверки `etcdctl`/`curl` из контейнера в этой сети; для `/api` — mTLS.

Остальные разделы README не менять.

### 3.4. `AGENTS.md`

Заменить действующий абзац «Порты docker-контейнеров в тестах — динамические»
на точечный текст:

```markdown
⚠️ **Порты docker-контейнеров в тестах — динамические.** Это правило относится
к тестовому контуру: тесты НЕ хардкодят host-порты и диапазоны, получают
фактически выделенный порт или свободный диапазон на рантайме и строят
assertions на фактическое значение. Testcontainers может публиковать порты
только собственных контейнеров тест-харнесса, динамически и без литералов.
Прод-контур EtcdNode host-портов не имеет: seed, managed-узлы и API работают
только по DNS-именам внутри единой docker-сети. Таймауты тестов короткие:
бюджеты бутстрапа в интеграционных фикстурах — не более 100 с (упавший прогон
должен падать быстро, а не висеть 300–600 с).
```

### 3.5. Не менять

- `docker/etcdnode/**`;
- `src/**`, `arch/**`;
- `deploy/tls/gen.sh`.

## 4. Порядок шагов

1. Внести правки §3.1–§3.4.
2. Локально проверить тексты grep-контролем §6.1.
3. Прогнать build → юниты → prepare → интеграцию §5.1–§5.4.
4. Убедиться, что docker-контур чист после интеграции.
5. Выполнить приёмочный подъём §5.5–§5.8.
6. Снять телеметрию §5.9 до удаления.
7. Выполнить полный teardown §5.10 и проверить остатки.
8. Финальный контроль §6.

## 5. Команды проверки (лог — в файл)

Все команды выполняются из корня worktree последовательно. Блоки §5.0–§5.8
выполняются в одной shell-сессии: переменные `GUID`, `RUN_DIR`, `NETWORK`,
`PROJECT`, `DATA_DIR`, `TLS_DIR`, `CURL_IMAGE` и `PHASE` сохраняются между
блоками. Общий каталог логов создаётся до прогонов и не попадает в git.

### 5.0. Параметры прогона

```bash
GUID="$(uuidgen | tr 'A-Z' 'a-z')"
RUN_DIR="/tmp/datacluster-stage3-${GUID}"
mkdir -p "$RUN_DIR/telemetry"
cat > "$RUN_DIR/run-params.txt" <<PARAMS
GUID=${GUID}
NETWORK=datacluster-contour-${GUID}
PROJECT=datacluster-${GUID}
DATA_DIR=${PWD}/deploy/etcd/data/etcd-seed-${GUID}
RUN_DIR=${RUN_DIR}
PARAMS
printf '%s\n' "$RUN_DIR" > /tmp/datacluster-stage3-last-run-dir
echo "RUN_DIR=$RUN_DIR" > "$RUN_DIR/run-params-path.log"
set -a; source "$RUN_DIR/run-params.txt"; set +a

fail_acceptance() {
  reason="$1"
  printf '%s\n' "$reason" > "$RUN_DIR/acceptance-failed.log"
  exit 1
}
```

Любая неудача гейта §5.5–§5.8 фиксируется в
`$RUN_DIR/acceptance-failed.log` и ведёт в §5.9; после `exit 1` состояние
восстанавливается новой shell-сессией по файлу-указателю §5.0.
Путь `run-params.txt` фиксируется в `/tmp/datacluster-stage3-last-run-dir` и
в `run-params-path.log`; после `exit 1` в новой shell-сессии восстановление
§5.9 берёт его из файла-указателя, а не из потерянных переменных.

### 5.1. Release build

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo \
  > "$RUN_DIR/build-release.log" 2>&1
```

Критерий: exit 0, финальная строка сборки есть, 0 ошибок, 0 предупреждений.

### 5.2. Юниты

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.UnitTests -c Release --no-build --nologo \
  > "$RUN_DIR/unit-etcdnode.log" 2>&1
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Core.UnitTests -c Release --no-build --nologo \
  > "$RUN_DIR/unit-shared-core.log" 2>&1
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Etcd.UnitTests -c Release --no-build --nologo \
  > "$RUN_DIR/unit-shared-etcd.log" 2>&1
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Docker.UnitTests -c Release --no-build --nologo \
  > "$RUN_DIR/unit-shared-docker.log" 2>&1
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Metrics.UnitTests -c Release --no-build --nologo \
  > "$RUN_DIR/unit-shared-metrics.log" 2>&1
```

Критерий: каждая серия exit 0, финальная строка прогона, `0 skipped`,
отчёт только Passed/Failed.

### 5.3. Prepare статики

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release \
  > "$RUN_DIR/e2e-prepare.log" 2>&1
docker image inspect datacluster/etcdnode:dev \
  > "$RUN_DIR/etcdnode-image-inspect.log" 2>&1
```

Критерий: exit 0, в логе есть `[PHASE]`-строки publish/build, образ существует.

### 5.4. Интеграция и чистота

Предусловие: `owns3:dev` уже собран внешним репозиторием `../OwnS3`; его
отсутствие — fail-fast, не Skip.

```bash
docker image inspect owns3:dev \
  > "$RUN_DIR/owns3-image-inspect.log" 2>&1 || {
  echo "owns3:dev is not present locally; do not build it in DataCluster" \
    > "$RUN_DIR/owns3-image-missing.log" 2>&1
  exit 1
}
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo \
  > "$RUN_DIR/integration-etcdnode.log" 2>&1
docker ps -a --format '{{.Names}}' > "$RUN_DIR/containers-after-it.log" 2>&1
docker network ls --format '{{.Name}}' > "$RUN_DIR/networks-after-it.log" 2>&1
docker volume ls --format '{{.Name}}' > "$RUN_DIR/volumes-after-it.log" 2>&1
```

Критерий: интеграция зелёная, `0 skipped`; в списках docker нет объектов
интеграционной серии. При падении — разбор только по логам; повторный прогон
без формулировки причин запрещён.

### 5.5. Подготовка TLS и env

Создать пер-прогонный TLS-каталог, не трогая возможный текущий пакет
`deploy/tls`:

```bash
TLS_DIR="$RUN_DIR/tls"
mkdir -p "$TLS_DIR"
cp deploy/tls/gen.sh "$TLS_DIR/gen.sh"
if ! bash "$TLS_DIR/gen.sh" > "$RUN_DIR/tls-gen.log" 2>&1; then
  echo "TLS generation failed" > "$RUN_DIR/tls-gen-gate-failed.log" 2>&1
  fail_acceptance "TLS generation failed"
fi
openssl x509 -in "$TLS_DIR/server.crt" -noout -text \
  > "$RUN_DIR/server-cert-text.log" 2>&1
if ! grep 'DNS:etcd-node-3' "$RUN_DIR/server-cert-text.log" \
  > "$RUN_DIR/server-san-check.log" 2>&1; then
  echo "server SAN does not contain DNS:etcd-node-3" \
    > "$RUN_DIR/server-san-gate-failed.log" 2>&1
  fail_acceptance "server SAN precheck failed"
fi
```

Сформировать `deploy/etcd/etcd.env` из правленного примера. PEM-значения —
одной строкой с literal `\n` вместо переводов строк:

```bash
python3 - "$TLS_DIR" > deploy/etcd/etcd.env <<'PY'
from pathlib import Path
import os, sys
tls = Path(sys.argv[1])
def pem(name):
    return (tls / name).read_text().strip().replace("\n", "\\n")
text = Path("deploy/etcd/etcd.env.example").read_text()
replacements = {
    "DC_CONTOUR_NETWORK=": f'DC_CONTOUR_NETWORK="{os.environ["NETWORK"]}"',
    "DATA_DIR=": f'DATA_DIR="{os.environ["DATA_DIR"]}"',
    "ETCDNODE_API_TLS_CERT=": f'ETCDNODE_API_TLS_CERT="{pem("server.crt")}"',
    "ETCDNODE_API_TLS_KEY=": f'ETCDNODE_API_TLS_KEY="{pem("server.key")}"',
    "ETCDNODE_API_TLS_CLIENT_CA=": f'ETCDNODE_API_TLS_CLIENT_CA="{pem("ca.pem")}"',
    "TLS_DIR=": f'TLS_DIR="{tls}"',
}
for key, value in replacements.items():
    lines = text.splitlines()
    matches = [i for i, line in enumerate(lines) if line.startswith(key)]
    assert len(matches) == 1, (key, matches)
    lines[matches[0]] = value
    text = "\n".join(lines) + "\n"
assert "PORT_RANGE" not in text
assert "ETCDNODE_DOCKER__ADVERTISED_HOST" not in text
print(text, end="")
PY

grep -E '^(DC_CONTOUR_NETWORK|DATA_DIR|TLS_DIR|ETCDNODE_API_TLS_(CERT|KEY|CLIENT_CA))=' \
  deploy/etcd/etcd.env > "$RUN_DIR/env-check.log" 2>&1
if grep -q 'PORT_RANGE\|ETCDNODE_DOCKER__ADVERTISED_HOST' deploy/etcd/etcd.env; then
  echo "forbidden port/advertising variables in etcd.env" \
    > "$RUN_DIR/env-forbidden-key.log" 2>&1
  fail_acceptance "forbidden variables in etcd.env"
fi
```

### 5.6. Подъём seed, health и mTLS

```bash
mkdir -p "$DATA_DIR"
docker network create "$NETWORK" > "$RUN_DIR/network-create.log" 2>&1
(cd deploy/etcd && docker compose -p "$PROJECT" --env-file etcd.env up -d) \
  > "$RUN_DIR/seed-up.log" 2>&1
```

Дождаться `healthy`. Общий бюджет 120 с; шаг опроса не больше 30 с. При
таймауте — телеметрия §5.9 и остановка без повторного запуска:

```bash
DEADLINE=$(( $(date +%s) + 120 ))
while [ "$(date +%s)" -lt "$DEADLINE" ]; do
  docker inspect -f '{{.State.Health.Status}}' etcd-seed \
    > "$RUN_DIR/seed-health-current.log" 2>&1
  grep -qx healthy "$RUN_DIR/seed-health-current.log" && break
  sleep 30
done
docker inspect -f '{{.State.Health.Status}}' etcd-seed > "$RUN_DIR/seed-health.log" 2>&1
if ! grep -qx healthy "$RUN_DIR/seed-health.log"; then
  echo "seed did not become healthy" \
    > "$RUN_DIR/seed-health-gate-failed.log" 2>&1
  fail_acceptance "seed health gate failed"
fi
if ! docker exec etcd-seed etcdctl --endpoints=http://localhost:2379 endpoint health \
  > "$RUN_DIR/seed-etcd-health.log" 2>&1; then
  echo "seed endpoint health command failed" \
    > "$RUN_DIR/seed-endpoint-health-gate-failed.log" 2>&1
  fail_acceptance "seed endpoint health command failed"
fi
if ! grep -Fq 'is healthy' "$RUN_DIR/seed-etcd-health.log"; then
  echo "seed endpoint health log has no healthy endpoint" \
    > "$RUN_DIR/seed-endpoint-health-content-gate-failed.log" 2>&1
  fail_acceptance "seed endpoint health content gate failed"
fi
```

Проверить отсутствие host-публикаций у seed ещё до его вывода:

```bash
docker inspect --format '{{json .}}' etcd-seed \
  > "$RUN_DIR/seed-inspect-before-removal.json" 2>&1
python3 - "$RUN_DIR/seed-inspect-before-removal.json" \
  > "$RUN_DIR/seed-no-host-ports-check.log" 2>&1 <<'PY'
import json, sys
item = json.load(open(sys.argv[1]))
bindings = item.get("HostConfig", {}).get("PortBindings", {})
assert not bindings, f"HostConfig.PortBindings is not empty: {bindings}"
ports = item.get("NetworkSettings", {}).get("Ports", {})
published = {port: value for port, value in ports.items() if value}
assert not published, f"NetworkSettings.Ports has HostPort entries: {published}"
print("no host ports")
PY
if [ $? -ne 0 ]; then
  echo "seed host-port gate failed before removal" \
    > "$RUN_DIR/seed-host-port-gate-failed.log" 2>&1
  fail_acceptance "seed host-port gate failed before removal"
fi
```

Проверить mTLS. Клиентский curl-образ должен уже быть локальным; автоматический
pull запрещён. При отсутствии — fail-fast и остановка:

```bash
CURL_IMAGE=curlimages/curl:latest
docker image inspect "$CURL_IMAGE" > "$RUN_DIR/curl-image-inspect.log" 2>&1 || {
  echo "curl client image is not present locally; do not pull automatically" \
    > "$RUN_DIR/curl-image-missing.log" 2>&1
  fail_acceptance "curl client image is absent"
}

docker run --rm --network "$NETWORK" --user "$(id -u):$(id -g)" \
  -v "$TLS_DIR:/certs:ro" --entrypoint sh "$CURL_IMAGE" -c \
  'curl --silent --show-error --output /dev/null --write-out "%{http_code}" --cacert /certs/ca.pem https://etcd-seed:8080/healthz' \
  > "$RUN_DIR/seed-healthz-no-client-cert.log" 2>&1
if ! grep -qx 200 "$RUN_DIR/seed-healthz-no-client-cert.log"; then
  echo "seed /healthz without client cert is not 200" \
    > "$RUN_DIR/seed-healthz-no-client-cert-gate-failed.log" 2>&1
  fail_acceptance "seed /healthz without client cert failed"
fi

docker run --rm --network "$NETWORK" --user "$(id -u):$(id -g)" \
  -v "$TLS_DIR:/certs:ro" --entrypoint sh "$CURL_IMAGE" -c \
  'curl --fail --silent --show-error --cacert /certs/ca.pem --cert /certs/seed.crt --key /certs/seed.key https://etcd-seed:8080/api/config' \
  > "$RUN_DIR/seed-api-config-with-client-cert.log" 2>&1
if ! grep -Fq '"source":"env"' "$RUN_DIR/seed-api-config-with-client-cert.log" \
   || ! grep -Fq '"docker"' "$RUN_DIR/seed-api-config-with-client-cert.log"; then
  echo "seed /api/config with client cert has unexpected body" \
    > "$RUN_DIR/seed-api-config-with-client-cert-gate-failed.log" 2>&1
  fail_acceptance "seed /api/config with client cert failed"
fi

docker run --rm --network "$NETWORK" --user "$(id -u):$(id -g)" \
  -v "$TLS_DIR:/certs:ro" --entrypoint sh "$CURL_IMAGE" -c \
  'curl --silent --show-error --output /dev/null --write-out "%{http_code}" --cacert /certs/ca.pem https://etcd-seed:8080/api/config' \
  > "$RUN_DIR/seed-api-config-without-client-cert-401.log" 2>&1
if ! grep -qx 401 "$RUN_DIR/seed-api-config-without-client-cert-401.log"; then
  echo "seed /api/config without client cert is not 401" \
    > "$RUN_DIR/seed-api-config-without-client-cert-401-gate-failed.log" 2>&1
  fail_acceptance "seed /api/config without client cert failed"
fi
```

Критерий: seed healthy; endpoint health ok; `/healthz` 200 без клиентского
серта; `/api/config` 200 с клиентским сертом; `/api/config` без него — 401.

Перед переходом к §5.7 зафиксировать, что seed ещё участник контура и жив:

```bash
if ! docker exec etcd-seed etcdctl --endpoints=http://localhost:2379 member list \
  > "$RUN_DIR/seed-member-before-declaration.log" 2>&1; then
  echo "seed member list command failed" \
    > "$RUN_DIR/seed-member-before-declaration-gate-failed.log" 2>&1
  fail_acceptance "seed member list before declaration failed"
fi
if ! grep -Fq 'http://etcd-seed:2380' "$RUN_DIR/seed-member-before-declaration.log"; then
  echo "seed is absent from member list before declaration" \
    > "$RUN_DIR/seed-member-before-declaration-gate-failed.log" 2>&1
  fail_acceptance "seed is absent from member list before declaration"
fi
docker inspect -f '{{.State.Status}}' etcd-seed \
  > "$RUN_DIR/seed-state-before-declaration.log" 2>&1
if ! grep -qx running "$RUN_DIR/seed-state-before-declaration.log"; then
  echo "seed container is not running before declaration" \
    > "$RUN_DIR/seed-state-before-declaration-gate-failed.log" 2>&1
  fail_acceptance "seed is not running before declaration"
fi
```

### 5.7. Декларация трёх managed-узлов и вывод seed

Поставить декларацию:

```bash
docker run --rm --network "$NETWORK" --user "$(id -u):$(id -g)" \
  -v "$TLS_DIR:/certs:ro" --entrypoint sh "$CURL_IMAGE" -c \
  'curl --fail --silent --show-error -X PUT -H "Content-Type: application/json" --data "{\"nodes\":3}" --cacert /certs/ca.pem --cert /certs/seed.crt --key /certs/seed.key https://etcd-seed:8080/api/etcd/config' \
  > "$RUN_DIR/put-nodes-3.log" 2>&1
```

Дождаться running-состояния `etcd-node-1..3`. Общий бюджет 300 с; шаг
опроса 5 с. При таймауте — телеметрия §5.9 и остановка:

```bash
DEADLINE=$(( $(date +%s) + 300 ))
EXPECTED_NODES=$(printf '%s\n' etcd-node-1 etcd-node-2 etcd-node-3 | sort)
while [ "$(date +%s)" -lt "$DEADLINE" ]; do
  docker ps -a --filter 'name=etcd-node-' \
    --format '{{.Names}}\t{{.State}}' \
    > "$RUN_DIR/nodes-running-current.log" 2>&1
  ACTUAL_NODES=$(awk '$2 == "running" { print $1 }' "$RUN_DIR/nodes-running-current.log" | sort)
  [ "$ACTUAL_NODES" = "$EXPECTED_NODES" ] && break
  sleep 5
done
ACTUAL_NODES=$(awk '$2 == "running" { print $1 }' "$RUN_DIR/nodes-running-current.log" | sort)
[ "$ACTUAL_NODES" = "$EXPECTED_NODES" ] || {
  echo "managed composition did not reach exactly etcd-node-1..3" \
    > "$RUN_DIR/composition-timeout.log" 2>&1
  fail_acceptance "managed composition gate failed"
}
```

Проверить доводку состава. Допускаются два канонических исхода:
либо ещё четыре voting-члена (seed + managed) при всех
`/etcd/nodes/<k>/state=RUNNING`, либо seed уже выведен и остановлен, а
member list содержит ровно три managed-члена. Иное состояние — продолжать
поллинг; при таймауте — телеметрия и разбор. В `etcdctl 3.5.21` поле
`isLearner` при `false` опускается; отсутствие поля трактуется как voting
(`false`). На приёмке используется эта же эквивалентная трактовка.

```bash
MEMBER_ENDPOINTS=http://etcd-node-1:2379,http://etcd-node-2:2379,http://etcd-node-3:2379
cat > "$RUN_DIR/check-members.py" <<'PY'
import json, pathlib, sys
run_dir = pathlib.Path(sys.argv[1])

def value(member, names):
    for name in names:
        if name in member:
            return member[name]
    return None

def members():
    try:
        with (run_dir / "member-list-current.json").open() as f:
            raw = json.load(f).get("members", [])
    except Exception:
        return {}
    result = {}
    for member in raw:
        name = value(member, ("name", "Name"))
        peers = value(member, ("peerURLs", "PeerURLs"))
        # etcdctl 3.5.21 опускает isLearner=false: отсутствие поля — voting.
        learner = value(member, ("isLearner", "IsLearner")) is True
        if learner or not isinstance(peers, list) or len(peers) != 1:
            return {}
        result[name] = peers[0]
    return result

def states():
    for k in (1, 2, 3):
        try:
            if (run_dir / f"state-{k}-current.log").read_text().strip().strip('"') != "RUNNING":
                return False
        except Exception:
            return False
    return True

def seed_state():
    try:
        return (run_dir / "seed-state-current.log").read_text().strip()
    except Exception:
        return "unknown"

managed = {f"etcd-node-{k}": f"http://etcd-node-{k}:2380" for k in (1, 2, 3)}
four = {"etcd-seed": "http://etcd-seed:2380"} | managed
actual = members()
if actual == four and states():
    print("SEED_REMOVAL")
elif actual == managed and states() and seed_state() == "exited":
    print("FINAL")
else:
    print(f"CONTINUE members={actual!r} seed_state={seed_state()!r}")
PY

DEADLINE=$(( $(date +%s) + 300 ))
PHASE=CONTINUE
while [ "$(date +%s)" -lt "$DEADLINE" ]; do
  docker exec etcd-node-1 etcdctl --endpoints="$MEMBER_ENDPOINTS" member list --write-out=json \
    > "$RUN_DIR/member-list-current.json" 2> "$RUN_DIR/member-list-current.err.log" || true
  for k in 1 2 3; do
    docker exec etcd-node-1 etcdctl --endpoints="$MEMBER_ENDPOINTS" \
      get "/etcd/nodes/${k}/state" --print-value-only \
      > "$RUN_DIR/state-${k}-current.log" 2> "$RUN_DIR/state-${k}-current.err.log" || true
  done
  docker inspect -f '{{.State.Status}}' etcd-seed \
    > "$RUN_DIR/seed-state-current.log" 2> "$RUN_DIR/seed-state-current.err.log" || true
  python3 "$RUN_DIR/check-members.py" "$RUN_DIR" \
    > "$RUN_DIR/membership-poll-current-check.log" 2>&1 || true
  PHASE=$(awk 'NR == 1 { print $1 }' "$RUN_DIR/membership-poll-current-check.log")
  [ "$PHASE" = "SEED_REMOVAL" ] || [ "$PHASE" = "FINAL" ] && break
  sleep 5
done
[ "$PHASE" = "SEED_REMOVAL" ] || [ "$PHASE" = "FINAL" ] || {
  echo "membership did not converge" > "$RUN_DIR/membership-poll-timeout.log" 2>&1
  fail_acceptance "membership convergence gate failed"
}
```

Если зафиксирован `SEED_REMOVAL`, дождаться автоматического вывода seed.
Если уже `FINAL`, пропустить. Бюджет 120 с, шаг 5 с. Seed руками не удалять:

```bash
if [ "$PHASE" != "FINAL" ]; then
  DEADLINE=$(( $(date +%s) + 120 ))
  while [ "$(date +%s)" -lt "$DEADLINE" ]; do
    docker exec etcd-node-1 etcdctl --endpoints="$MEMBER_ENDPOINTS" member list \
      > "$RUN_DIR/seed-removal-current.log" 2>&1
    docker inspect -f '{{.State.Status}}' etcd-seed \
      > "$RUN_DIR/seed-state-current.log" 2>&1
    if ! grep -q 'http://etcd-seed:2380' "$RUN_DIR/seed-removal-current.log" \
       && grep -qx exited "$RUN_DIR/seed-state-current.log"; then
      PHASE=FINAL
      break
    fi
    sleep 5
  done
fi
[ "$PHASE" = "FINAL" ] || {
  echo "seed was not removed/stopped" > "$RUN_DIR/seed-stop-timeout.log" 2>&1
  fail_acceptance "seed removal gate failed"
}
```

Финальный гейт: ровно три voting-члена `etcd-node-1..3`, без seed, с
ожидаемыми peer-URL; все endpoint healthy; все `/healthz` доступны. Здесь
применяется та же эквивалентная трактовка: отсутствие `isLearner` — voting.

```bash
if ! docker exec etcd-node-1 etcdctl --endpoints="$MEMBER_ENDPOINTS" endpoint health \
  > "$RUN_DIR/final-endpoint-health.log" 2>&1; then
  echo "final endpoint health command failed" \
    > "$RUN_DIR/final-endpoint-health-gate-failed.log" 2>&1
  fail_acceptance "final endpoint health command failed"
fi
for node in etcd-node-1 etcd-node-2 etcd-node-3; do
  if ! grep -Fq "${node}:2379 is healthy" "$RUN_DIR/final-endpoint-health.log"; then
    echo "final endpoint health log has no healthy $node" \
      > "$RUN_DIR/final-endpoint-health-content-gate-failed.log" 2>&1
    fail_acceptance "final endpoint health content gate failed"
  fi
done
docker exec etcd-node-1 etcdctl --endpoints="$MEMBER_ENDPOINTS" member list --write-out=json \
  > "$RUN_DIR/final-member-list.json" 2> "$RUN_DIR/final-member-list.err.log"
python3 - "$RUN_DIR/final-member-list.json" \
  > "$RUN_DIR/final-member-list-check.log" 2>&1 <<'PY'
import json, sys
members = json.load(open(sys.argv[1])).get("members", [])
def value(member, names):
    for name in names:
        if name in member:
            return member[name]
    return None
expected = {f"etcd-node-{k}": f"http://etcd-node-{k}:2380" for k in (1, 2, 3)}
assert len(members) == 3, f"expected 3 members, got {len(members)}"
actual = {}
for member in members:
    name = value(member, ("name", "Name"))
    peers = value(member, ("peerURLs", "PeerURLs"))
    learner = value(member, ("isLearner", "IsLearner")) is True
    assert name in expected, f"unexpected member {name!r}"
    assert not learner, f"{name} is not voting"
    assert peers == [expected[name]], f"{name} peer URLs: {peers!r}"
    actual[name] = peers[0]
assert actual == expected, f"member set mismatch: {actual!r}"
print("final member list gate passed")
PY
[ $? -eq 0 ] || {
  echo "final member list gate failed" \
    > "$RUN_DIR/final-member-list-gate-failed.log" 2>&1
  fail_acceptance "final member list gate failed"
}
for node in etcd-node-1 etcd-node-2 etcd-node-3; do
  docker run --rm --network "$NETWORK" --user "$(id -u):$(id -g)" \
    -v "$TLS_DIR:/certs:ro" --entrypoint sh "$CURL_IMAGE" -c \
    'curl --silent --show-error --output /dev/null --write-out "%{http_code}" --cacert /certs/ca.pem --cert /certs/seed.crt --key /certs/seed.key https://'"$node"':8080/healthz' \
    > "$RUN_DIR/final-${node}-healthz.log" 2>&1
  if ! grep -qx 200 "$RUN_DIR/final-${node}-healthz.log"; then
    echo "final $node /healthz is not 200" \
      > "$RUN_DIR/final-${node}-healthz-gate-failed.log" 2>&1
    fail_acceptance "final $node /healthz failed"
  fi
done
```

### 5.8. Проверка отсутствия host-портов

Проверить seed и все managed-узлы. Для `NetworkSettings.Ports` значения `null`
допустимы; любое непустое значение с `HostPort` — публикация. Файлы инспекций
сохраняются как телеметрия:

```bash
: > "$RUN_DIR/no-host-ports-check.log"
for container in etcd-seed etcd-node-1 etcd-node-2 etcd-node-3; do
  docker inspect --format '{{json .}}' "$container" \
    > "$RUN_DIR/telemetry/${container}.inspect.json" 2>&1
  python3 - "$RUN_DIR/telemetry/${container}.inspect.json" \
    >> "$RUN_DIR/no-host-ports-check.log" 2>&1 <<'PY'
import json, sys
item = json.load(open(sys.argv[1]))
name = item.get("Name", "?").lstrip("/")
bindings = item.get("HostConfig", {}).get("PortBindings", {})
assert not bindings, f"{name}: HostConfig.PortBindings is not empty: {bindings}"
ports = item.get("NetworkSettings", {}).get("Ports", {})
published = {port: value for port, value in ports.items() if value}
assert not published, f"{name}: NetworkSettings.Ports has HostPort entries: {published}"
print(f"{name}: no host ports")
PY
  if [ $? -ne 0 ]; then
    echo "host-port gate failed for $container" \
      > "$RUN_DIR/host-port-gate-failed.log" 2>&1
    fail_acceptance "host-port gate failed for $container"
  fi
done
```

Критерий: все четыре строки проверки есть, exit 0; seed инспектирован и до
вывода, и в финале.

### 5.9. Телеметрия до удаления

Выполняется после успешного финала и немедленно после любой неудачи приёмки.
Гейты §5.5–§5.8 пишут признак в `acceptance-failed.log`. Если неудача обработана
`exit 1`, открыть новую shell-сессию, восстановить переменные прогона по
файлу-указателю §5.0, отметить признак неудачи, снять телеметрию и выполнять
§5.10 в этой же восстановленной сессии. Для
отсутствующего контейнера записать факт отсутствия:

```bash
RUN_DIR="$(cat /tmp/datacluster-stage3-last-run-dir)"
export RUN_DIR
set -a
source "$RUN_DIR/run-params.txt"
set +a
TLS_DIR="${TLS_DIR:-$RUN_DIR/tls}"
CURL_IMAGE="${CURL_IMAGE:-curlimages/curl:latest}"
if [ -s "$RUN_DIR/acceptance-failed.log" ]; then
  PHASE=FAILED
  cp "$RUN_DIR/acceptance-failed.log" "$RUN_DIR/acceptance-failure-recorded.log"
fi
mkdir -p "$RUN_DIR/telemetry"
for container in etcd-seed etcd-node-1 etcd-node-2 etcd-node-3; do
  if docker container inspect "$container" > /dev/null 2>&1; then
    docker logs --timestamps "$container" \
      > "$RUN_DIR/telemetry/${container}.log" 2>&1
    docker inspect "$container" \
      > "$RUN_DIR/telemetry/${container}.inspect.json" 2>&1
  else
    echo "container absent" > "$RUN_DIR/telemetry/${container}.absent.log" 2>&1
  fi
done
docker ps -a --filter 'name=etcd-' \
  --format '{{.Names}}\t{{.State}}\t{{.Status}}' \
  > "$RUN_DIR/telemetry/docker-ps-before-teardown.log" 2>&1
```

При падении приёмки после телеметрии выполнить полный teardown §5.10, затем
остановить работу и не перезапускать сценарий до формулировки всех причин по
логам.

### 5.10. Полный teardown и остатки

Порядок: managed-контейнеры и их тома → compose seed → сеть → данные/env →
TLS пер-прогона. Каждый шаг — с логом:

```bash
docker rm -f etcd-node-1 etcd-node-2 etcd-node-3 \
  > "$RUN_DIR/teardown-nodes.log" 2>&1
docker volume rm \
  etcd-node-1-data etcd-node-1-snapshots \
  etcd-node-2-data etcd-node-2-snapshots \
  etcd-node-3-data etcd-node-3-snapshots \
  > "$RUN_DIR/teardown-node-volumes.log" 2>&1
(cd deploy/etcd && docker compose -p "$PROJECT" --env-file etcd.env down) \
  > "$RUN_DIR/teardown-compose.log" 2>&1
docker volume rm etcd-seed-snapshots \
  > "$RUN_DIR/teardown-seed-volume.log" 2>&1
docker network rm "$NETWORK" > "$RUN_DIR/teardown-network.log" 2>&1
rm -rf "$DATA_DIR"
rm -f deploy/etcd/etcd.env
rm -rf "$RUN_DIR/tls"
```

Записать полные списки остатков:

```bash
docker ps -a --format '{{.Names}}' > "$RUN_DIR/residue-containers.log" 2>&1
docker network ls --format '{{.Name}}' > "$RUN_DIR/residue-networks.log" 2>&1
docker volume ls --format '{{.Name}}' > "$RUN_DIR/residue-volumes.log" 2>&1
```

Критерий: в списках нет объектов прогона:
`etcd-seed`, `etcd-node-1..3`, `$NETWORK`,
`etcd-seed-snapshots`, `etcd-node-<k>-data`, `etcd-node-<k>-snapshots`;
нет `deploy/etcd/etcd.env` и `$DATA_DIR`. Правленный env-пример, compose и
документация остаются.

## 6. Финальный контроль

### 6.1. Документы и deploy

```bash
! grep -RniE 'PORT_RANGE|ADVERTISED_HOST|ProbeHost|окно портов|host-порт' \
  deploy/etcd/etcd.env.example deploy/etcd/docker-compose.yml README.md \
  > "$RUN_DIR/grep-docs-forbidden.log" 2>&1
! grep -nE 'PORT_RANGE|ADVERTISED_HOST|ProbeHost' AGENTS.md \
  > "$RUN_DIR/grep-agents-forbidden-config-check.log" 2>&1
grep -n 'host\.docker\.internal' deploy/etcd/etcd.env.example \
  deploy/etcd/docker-compose.yml README.md AGENTS.md \
  > "$RUN_DIR/grep-host-docker-internal.log" 2>&1 || true
```

Ожидание: оба негативных лога пусты. В
`grep-host-docker-internal.log` допустима только строка env-примера с
`ETCDNODE_DOCKER__HOSTS__0__NAME` — имя docker-хоста Plain-транспорта, не
DNS-цель проб. В compose, README и `AGENTS.md` — 0 попаданий. Широкий запрет
`host-порт*` к `AGENTS.md` не применяется: обязательный текст §3.4 объясняет
правило динамических тестовых портов и отсутствие host-портов в проде.

```bash
grep -q 'наружу портов нет' README.md \
  > "$RUN_DIR/readme-no-host-ports-check.log" 2>&1
grep -Fq 'Прод-контур EtcdNode host-портов не имеет' AGENTS.md \
  > "$RUN_DIR/agents-production-no-host-ports-check.log" 2>&1
! grep -nE 'ports:|PortBindings|host\.docker\.internal' deploy/etcd/docker-compose.yml \
  > "$RUN_DIR/compose-no-host-publish-check.log" 2>&1
```

### 6.2. docker/etcdnode и рабочее дерево

```bash
git diff --exit-code -- docker/etcdnode > "$RUN_DIR/docker-dir-clean.log" 2>&1
git status --short > "$RUN_DIR/git-status-final.log" 2>&1
```

Критерий: `docker/etcdnode` без diff; в статусе только целевые файлы этапа
и артефакт этапа.

## 7. Риски и митигации

| Риск | Суть | Митигация |
|---|---|---|
| Потеря динамических значений | сеть/DATA_DIR/проект нужны в teardown | один `GUID`, `run-params.txt`, единые имена логов |
| Seed останавливается сам | lifecycle может вывести seed сразу после состава | поллинг принимает оба канонических исхода; seed руками не удалять; inspect seed сохраняется |
| Конфликт имён | старый `etcd-seed` или managed-узлы искажают прогон | подъём только на чистом docker-контуре; объекты текущего GUID own-only |
| PEM в env | raw-переносы внутри значения недопустимы | значения одной строкой с literal `\n`; precheck в §5.5 |
| TLS-серт не покрывает имена | curl отклонит handshake | серверный SAN должен содержать `DNS:etcd-node-3`; precheck в §5.5 |
| curl-контейнер недоступен | автоматический pull запрещён | precheck локального `curlimages/curl`; при отсутствии fail-fast |
| Отсутствует `owns3:dev` | интеграция падает | precheck в §5.4; не собирать в DataCluster, не превращать в Skip |
| Ложная проверка host-портов | Docker отдаёт `{}` или `null` в `NetworkSettings.Ports` | проверять отсутствие фактических `HostPort`; `{}`/`null` — нет публикации |
| Docker.sock | полный доступ к хосту | монтировать только по штатному compose; destructive docker-операции только в teardown |
| Остатки docker-объектов | сети/тома искажают следующие серии | own-only teardown, финальные списки остатков, телеметрия до удаления |
| TreatWarningsAsErrors | предупреждение ломает build | код не правится; при падении — разбор состояния этапа 2, правки только через отдельное решение |
| Правка AGENTS.md | служебный документ проекта | править только точечный абзац §3.4; других правил не касаться |

## 8. Критерии готовности

- `deploy/etcd/etcd.env.example`, `deploy/etcd/docker-compose.yml`,
  `README.md`, `AGENTS.md` соответствуют §3 и не содержат port-range,
  `ADVERTISED_HOST`, `ProbeHost`, host-публикаций и окна портов.
- `docker/etcdnode` и код без изменений.
- Release build зелёный; все юнит-серии и интеграция зелёные, `0 skipped`.
- `DataCluster.E2ePrepare` зелёный, образ `datacluster/etcdnode:dev` свежий.
- Seed развёрнут с GUID-сетью, GUID-DATA_DIR и GUID-compose-проектом.
- TLS и mTLS проверены: `/healthz`, `/api/config` с сертом, 401 без серта.
- `PUT /api/etcd/config {"nodes":3}` доведён до `etcd-node-1..3`.
- Финал: ровно три voting-члена, endpoint health зелёный, `/healthz`
  всех managed-узлов зелёный, seed выведен и остановлен.
- У seed и всех managed-узлов `HostConfig.PortBindings` пуст и
  `NetworkSettings.Ports` не содержит `HostPort`.
- Телеметрия снята до удаления; полный teardown выполнен; остатков нет.

## 9. Что не проверяется

- AdminPanel и другие потребители API, кроме curl-клиента с сертом `seed`.
- Реальные S3/OwnS3-слепки, восстановление из S3 и политика бакета.
- Swarm, multi-host, Docker TLS/SSH-транспорт, overlay-сеть.
- Отказоустойчивость: потеря managed-узла, потеря кворума, авто-замена.
- Нагрузочные и долговременные сценарии, ротация CA.
- Поведение внешних потребителей etcd вне docker-сети.
- Публикация локальных образов в registry.
