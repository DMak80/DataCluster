# Артефакт Task 1 этапа 9: канон `arch/s3worker/**` — сверка со спекой до кода

Worktree: `.worktrees/feat-s3worker-stage-9`, ветка `feat-s3worker-stage-9`, база `8e895f9`.
План: `docs/superpowers/2026-12-20-datacluster-s3worker/stage-9/plan.md` §4 Task 1.
Спека: `docs/superpowers/2026-12-20-datacluster-s3worker/spec.md` (§3.4, §6, §7, §8).
Логи: `/tmp/datacluster-stage9-checks/`.

## Чек-лист

- [x] Шаг 1 (красная фаза): grep-проверки до правок
- [x] Шаг 2 (зелёная фаза, до кода): три подтверждённые правки канона + сверка со спекой
- [x] Шаг 3 (проверки): grep-проверки, `git diff --check`, `git diff --stat arch/`

## Шаг 1 (красная фаза)

Лог: `/tmp/datacluster-stage9-checks/canon-red.log`. Все ожидания подтверждены:

1. `grep -n '643d388' arch/s3worker/README.md` → `EXIT=0`, ровно 1 строка (`:97`: `§3, спека \`643d388\` §3.1, именем и разделом в тексте без ссылки`).
2. `grep -c 'IClusterSecretsProvider' arch/s3worker/processes/a-provisioning.md` → `0` (`EXIT=1`).
3. `grep -c 'TestLabelKey' arch/s3worker/08-operability.md` → `0` (`EXIT=1`).
4. `grep -rn '](\.\./etcdnode\|](\.\./adminpanel\|](\.\./\.\./' arch/s3worker/` → пусто (`EXIT=1`).
5. `grep -rn 'put-with-lease\|lease TTL\|AdvertisedHost' arch/s3worker/` → пусто (`EXIT=1`).

## Шаг 2 (зелёная фаза, до кода)

Внесены ровно три подтверждённые правки, ничего сверх:

1. `arch/s3worker/README.md:97`: «спека `643d388` §3.1» → «спека `docs/superpowers/2026-12-20-datacluster-s3worker/spec.md` §3.1» (именем файла и разделом в тексте без markdown-ссылки).
2. `arch/s3worker/processes/a-provisioning.md` (P2): добавлена оговорка о шве `IClusterSecretsProvider.EnsureAsync` (put-if-absent): до подключения `ClusterSecretsStore` (этап 10) stage-9 реализация возвращает `Success(null)` + journal-диагностику `secrets-deferred` без записи ключа `secrets`, P2 продолжает и P5 публикует `endpoints`; этап 10 подключает `Ensure` без правки автомата A; источник контракта `ClusterSecretsStore` — `[04-security.md](../04-security.md) §1` (ссылка на соседний уровень 3, факты не дублируются).
3. `arch/s3worker/08-operability.md` §5: в перечень `S3Worker:Docker` добавлены `TestLabelKey=""`, `TestLabelValue=""` с пояснением — необязательные ключи тестовой атрибуции docker-объектов для GUID-изоляции интеграционных прогонов, по умолчанию пустые, в прод-контуре не задаются.

Сверка со спекой §3.4/§6/§8 и фактами этапа 8 (логи `/tmp/datacluster-stage9-checks/stage8-facts.log`, `specbuilder.log`):

- `01-placement.md` §1–§5, `02-cluster-lifecycle.md` §1–§4, `processes/{a,b,c}.md`, `processes/enums.md` §1–§3, `07-api.md` §1/§3, `08-operability.md` §1–§3/§5 соответствуют спеке: канал 3 `/api/s3worker/*` (settings/read/delete/heartbeat/server-cert), DNS `s3w-<C>-<I>` и контейнерный порт `9000` без host-публикации, единая сеть `/settings/docker/network`, `CN adminpanel` для прикладного API, `EnableSeedEndpoint=false`, валидация §3 (имя, `owns3`, 0..9, placement, cpu/mem/disk, `etcd_backup` 409/422, `version(config)==0`), автоматы P0–P5 / X0–X3 / C и таблицы перечислений.
- Факты этапа 8: `Program.cs` поднимает `/healthz`, `/metrics`, `/api/config`, `ClientCertAuthMiddleware` + `AdminPanelCnMiddleware`; `SettingsClient` реализует три операции настроек канала 3; `S3WorkerEnv` читает `S3WORKER_API__TLS__CLIENT_*`, `S3W_ETCD_BACKUP_*`, `S3WORKER_API__ETCD_NODES/INSTANCE/ADVERTISE_URL` с fail-fast на полупаре; `S3WorkerSpecBuilder` инжектирует 5 env, `docker.sock`, сеть из `/settings/docker/network`, `RestartPolicy="no"` и не инжектирует `S3WORKER_DOCKER__*`; `HealthState` отдаёт 4 существующие секции. Других правок канона не потребовалось и не внесено.

## Шаг 3 (проверки)

Лог: `/tmp/datacluster-stage9-checks/canon-green.log`. Все критерии готовности выполнены:

| Проверка | Факт |
|---|---|
| `grep -rn '643d388' arch/s3worker/` | пусто, `EXIT=1` |
| `grep -c 'IClusterSecretsProvider' arch/s3worker/processes/a-provisioning.md` | `1`, `EXIT=0` |
| `grep -c 'TestLabelKey' arch/s3worker/08-operability.md` | `1`, `EXIT=0` |
| `grep -rn '](\.\./etcdnode\|](\.\./adminpanel\|](\.\./\.\./' arch/s3worker/` | пусто, `EXIT=1` |
| `git diff --check` | `EXIT=0` |
| `git diff --stat arch/` | ровно 3 файла: `08-operability.md`, `README.md`, `processes/a-provisioning.md` (`14 insertions(+), 4 deletions(-)`) |

## Итог и непроверенное

**Итог:** Task 1 выполнена целиком за один заход; канон `arch/s3worker/**` сверён со спекой §3.4/§6/§8 и фактами этапа 8, внесены ровно три подтверждённые правки, все проверки Шага 3 зелёные. Код и канон других этапов не тронуты.

**Не проверено (по скоупу Task 1):** сборка и тесты не запускались (Task 1 — 0 юнитов, только grep/diff); реализация Tasks 2–7, живой docker-контур, `owns3:dev`, сборка и интеграционные прогоны не проверялись.
