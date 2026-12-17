# Ревью кода этапа 3 — развёртывание, документация, приёмка

- Вид: ревью кода, первое. Дата: 2026-12-17.
- Ревьюится: незакоммиченное состояние worktree `feat-datacluster-etcdnode`
  (`git status`: новые `AGENTS.md`, `README.md`, `arch/`, `deploy/`,
  `docs/superpowers/.../stage-3/`; HEAD `95f15f4`) против
  `spec.md` (разделы 6–8) и `stage-3/plan.md`.
- Источник сравнения: `/Users/demakaev/ZCodeProject/pg` (только чтение).
- Логи приёмки: `/tmp/datacluster-stage3-7120743ad15141d8a309c2bfd7c0194a/` (только чтение).

## Что сверялось

- Спека: §6 (документация), §7 (развёртывание и приёмка), §8 (этап 3).
- План: `stage-3/plan.md` (разделы 1–9).
- Канон: `arch/etcdnode/**` DataCluster против `pg/arch/etcdnode/**`.
- Код/тесты: проверено только отсутствие правок (`git status` — без
  модификаций трекаемых файлов); содержимое `src/**` в объём ревью не входит.

## Метод

Только чтение: файлы диффа, сравнение с pg, grep по маркерам
(`pgworker`, `PGW_`, `kfw`, вне-скоуповые ссылки `arch/**`), чтение логов
приёмки. Ничего не запускалось; единственный изменённый файл — этот отчёт.

## Вердикт

**Принимается.** Счётчики: Критично 0, Высокая 0, Средняя 0, Низкая 0,
NIT 0. Открытых пунктов нет.

Отклонение исполнителя `ETCDNODE_SNAPSHOTS__RETENTION_FILES` 10→3 —
корректно и необходимо: перенесённый агент fail-fast'ится на
`RetentionFiles > RetentionObjects` (`src/DataCluster.EtcdNode.App/EtcdStartupChecks.cs:38-41`;
канон `arch/etcdnode/01-agent.md:144-145`, `arch/etcdnode/08-operability.md:107-108`);
значение pg-примера 10 нарушало канон, 3 — удовлетворяет (≥3 и ≤ RetentionObjects=3).
Подтверждено логами приёмки: до правки seed падал в crash-loop с этим же
сообщением (`seed-logs-early.log`), после правки и recreate — healthy
(`seed-mtls-healthz.log`, `seed-health.log`).

По логам приёмки подтверждено: Release-сборка 0 warnings/0 errors; юниты
5 проектов — 500 passed, 0 skipped; интеграция — 40 passed, 0 skipped;
`[PHASE]`-строки prepare; seed healthy; mTLS `/healthz`/`/api/config` +
негативная проверка без клиентского серта; `PUT {"nodes":3}` доведён до
`etcd-node-1..3` running со state=RUNNING; seed вывелся
(`final-member-list.json` — ровно 3 voting `etcd-node-1..3`, без seed,
peer-URL канонические; `seed-state-current.log` = exited); endpoint health
и `/healthz` всех трёх узлов ok; teardown-логи чисты — контейнеров/сетей/
томов с тегами прогона (`datacluster-contour-…`, `etcd-seed`, `etcd-node-*`,
`etcdn-`) в `residue-*.log` нет.

Отклонения от буквы спеки/плана, принятые как обоснованные:
- `TLS_DIR=../tls` вместо `TLS_DIR=./tls` (спека §7): пакет лежит в
  `deploy/tls` рядом с `deploy/etcd`, копирование пакета планом не
  предусматривалось; указание задачи ревью подтверждает `../tls`.
- `RETENTION_FILES` 10→3 (см. выше) — правка env-примера не была
  перечислена в плане 4.2, продиктована fail-fast агента и каноном.

Не проверяется чтением (рантайм/внешнее): принадлежность оставшейся в
`residue-networks.log` сети `9b213c9a-…` (не объект прогона — сеть прогона
`datacluster-contour-7120…` удалена, тегов `etcdn-/etcdm-/etcdl-` нет;
имя в формате Testcontainers-сессии, вероятно чужой остаток) — атрибуция
чтением логов невозможна.

## Пункты

Открытых замечаний нет.

Наблюдения (не дефекты, к правке не ведут):
- В `deploy/etcd/etcd.env.example:40` сохранена ссылка на окна
  «30100–30999 тестов и 18100–18199 стенда pg» — это дословные значения
  спеки §7, поэтому не дефект; в DataCluster «стенд pg» не существует —
  при следующем касании формулировку стоит уточнить в спеке/каноне.
- В `arch/etcdnode/01-agent.md:108`, `04-placement.md:17,97` пример
  PortRange 18100–18199 — pg-стендовые значения, перенесённые каноном как
  иллюстрация; спека эти числа не переопределяла.
- Процесс приёмки: поллинг доводки состава истёк по 300-секундному бюджету
  (`membership-poll-timeout.log`, 15:48), после чего доводка была
  продолжена и сошлась к `FINAL` (`membership-poll-current-check.log`,
  `final-member-list-check.log`); seed-контейнер в ходе приёмки
  пересоздавался (`seed-recreate.log`) после разбора crash-loop по
  RETENTION_FILES. Итоговые гейты пройдены; это процессные факты, дефектом
  диффа не являются.

## Итог

Замечаний нет: 0 Критично, 0 Высокая, 0 Средняя, 0 Низкая, 0 NIT.
Этап 3 принимается.
