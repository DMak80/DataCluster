# Артефакт Task 1 этапа 10: канон `arch/s3worker/**` — сверка со спекой до кода

Worktree: `.worktrees/feat-s3worker-stage-10`, ветка `feat-s3worker-stage-10`, база `43a3045`.
План: `docs/superpowers/2026-12-20-datacluster-s3worker/stage-10/plan.md` §4 Task 1.
Спека: `docs/superpowers/2026-12-20-datacluster-s3worker/spec.md` (§3.4, §5, §6.1–§6.3, §7, §8 этап 10).
Логи: `/tmp/datacluster-stage10-checks/`.

## Чек-лист

- [x] Шаг 1 (красная фаза): grep-проверки до правок
- [x] Шаг 2 (зелёная фаза, до кода): правки канона в двух файлах + сверка со спекой
- [x] Шаг 3 (проверки): grep-проверки, `git diff --check`, `git diff --stat arch/`

## Шаг 1 (красная фаза)

Лог: `/tmp/datacluster-stage10-checks/t1-red.log`. Все ожидания подтверждены:

1. `grep -c 'ClusterSecretsStore' arch/s3worker/processes/a-provisioning.md` → `2`, `EXIT=0` (переходная оговорка `:56` и ссылка на источник контракта `:60`).
2. `grep -c 'secrets-deferred' arch/s3worker/processes/a-provisioning.md` → `1`, `EXIT=0` (`:57`).
3. `grep -c 'S3Worker__Bucket' arch/s3worker/08-operability.md` → `0`, `EXIT=1` (нет упоминания env-переопределения).
4. `grep -rn '](\.\./etcdnode\|](\.\./adminpanel\|](\.\./\.\./' arch/s3worker/` → пусто, `EXIT=1`.

## Шаг 2 (зелёная фаза, до кода)

Внесены ровно две подтверждённые правки канона, ничего сверх (до кода):

1. `arch/s3worker/processes/a-provisioning.md` (P2, `:55-60`): снята переходная оговорка этапа 9 (`IClusterSecretsProvider.EnsureAsync`, `Success(null)`, `secrets-deferred`, «этап 10 подключает Ensure без правки автомата A»). Зафиксировано: «Ensuring per-cluster secrets выполняет `ClusterSecretsStore` ([04-security.md](../04-security.md) §1): put-if-absent поверх канала 3 (клэйм `<C>` + проверка отсутствия ключа + послезаписная сверка; проигрыш гонки → re-read, первый записавший — истина)». Формулировка «далее на каждый инстанс: ленивый выпуск PKI» сохранена; отказ ensure-secrets не повторён (уже в `:54` и `:104`). Ссылка `[04-security.md](../04-security.md)` — соседний уровень 3, формат ключа не дублируется.
2. `arch/s3worker/08-operability.md` §5 (`:156`, `:200-201`): строка `S3Worker:Bucket` дополнена определением обязательного ключа конфигурации установки (переопределение env `S3Worker__Bucket`), без дефолта, fail-fast старта при отсутствии/невалидном имени по паттерну S3-бакета (3–63 `[a-z0-9-]`, края — буква/цифра), одного имени на всех инстансах и кластерах установки; сохранено создание per-install бакета на каждом инстансе ownS3 со ссылкой `[02-cluster-lifecycle.md](02-cluster-lifecycle.md) §5`. В перечень fail-fast валидаций старта добавлено «отсутствие/невалидное имя `S3Worker:Bucket`» (без повтора паттерна).

Сверка со спекой §6.2–§6.3 и каноном `04-security.md` §1–§3, `02-cluster-lifecycle.md` §2/§5, `08-operability.md` §5, P1–P3:

- `spec.md` §6.2: подстановка ключа `backups` из спец-пары `S3W_ETCD_BACKUP_*`, полупара — fail-fast старта, создание без полной пары — 422, идемпотентный `CreateBucket` `etcd-backups` на каждом инстансе etcd-backup кластера; §6.3: per-install `S3Worker:Bucket` одно имя на установку, root-кред из `secrets`, дополнительно `etcd-backups` — отражено в P2/P3, `04-security.md` §1–§3 и `02-cluster-lifecycle.md` §2/§5 без расхождений.
- Факты кода на базе `43a3045` (проверено чтением `S3WorkerEnv.cs`, `Stage9DeferredProviders.cs`, `ProvisioningProcess.cs`, `appsettings.json`): полупара `S3W_ETCD_BACKUP_*` — fail-fast до `:8080`; `DeferredSecretsProvider` ещё возвращает `Success(null)` + `secrets-deferred`, `DeferredBucketProvisioner` — шов P3; `Bucket` в `appsettings.json` пока отсутствует. Это соответствует плану этапа 10: канон опережает код, `ClusterSecretsStore` и fail-fast `S3Worker:Bucket` подключаются Tasks 2–5, автомат A не меняется.

## Шаг 3 (проверки)

Лог: `/tmp/datacluster-stage10-checks/t1-green.log`. Все критерии готовности выполнены:

| Проверка | Факт |
|---|---|
| `grep -c 'secrets-deferred' arch/s3worker/processes/a-provisioning.md` → `0` | `0`, `EXIT=1` (grep -c на нуле совпадений) |
| `grep -c 'послезаписная сверка' arch/s3worker/processes/a-provisioning.md` → `1` | `1`, `EXIT=0` |
| `grep -c 'ensure-secrets' arch/s3worker/processes/a-provisioning.md` → `2` | `2`, `EXIT=0` (только `:54` и `:104`) |
| `grep -c 'S3Worker__Bucket' arch/s3worker/08-operability.md` → `1` | `1`, `EXIT=0` |
| `grep -c 'S3Worker:Bucket' arch/s3worker/08-operability.md` → `2` | `2`, `EXIT=0` (`:156` и fail-fast `:205`) |
| `grep -rn '](\.\./etcdnode\|](\.\./adminpanel\|](\.\./\.\./' arch/s3worker/` → пусто | пусто, `EXIT=1` |
| `git diff --check` → `EXIT=0` | `EXIT=0` |
| `git diff --stat arch/` → ровно 2 файла | 2 файла: `08-operability.md` (`12 ++++++---`), `processes/a-provisioning.md` (`10 ++++------`), `13 insertions(+), 9 deletions(-)` |

## Итог и непроверенное

**Итог:** Task 1 выполнена целиком за один заход; канон `arch/s3worker/**` сверён со спекой §6.2–§6.3 и фактами этапа 9, внесены ровно две подтверждённые правки, все проверки Шага 3 зелёные. Код, канон других этапов, бюджеты и таймауты не тронуты.

**Не проверено (по скоупу Task 1):** сборка и тесты не запускались (Task 1 — 0 юнитов, только grep/diff); реализация Tasks 2–7, fail-fast `S3Worker:Bucket` в коде, живой docker-контур, `owns3:dev`, сборка и интеграционные прогоны не проверялись.
