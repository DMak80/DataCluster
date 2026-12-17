# Ревью этапа 3 (код/приёмка, повторное после высокой правки плана N1) — DataCluster: только внутренняя docker-сеть

## 1. Что ревьюется

Повторное ревью кода этапа 3, 2026-12-17, после правки плана по пункту N1
первого ревью (Высокая). Объект — незакоммиченный дифф worktree
`feat-datacluster-internal-network` (HEAD `f0a51b7` без изменений):
`deploy/etcd/etcd.env.example`, `deploy/etcd/docker-compose.yml`, `README.md`,
`AGENTS.md` (все — modified) и артефакты
`docs/superpowers/2026-12-17-datacluster-internal-network/stage-3/`
(untracked: `plan.md`, `review.md`). По заданию лида дополнительно проверена
правка плана `stage-3/plan.md` §5.7. Логи приёмки:
`/tmp/datacluster-stage3-6b5322fb-8b0f-4fa9-b5d0-0f8a6a9e0f97/`.

## 2. Что сверялось

- Правка N1 плана: `stage-3/plan.md` §5.7 (описание поллинга, скрипт
  `check-members.py`, текст и скрипт финального гейта) — закрыт ли пункт и
  точечна ли правка.
- Неизменность диффа этапа 3 после первого ревью: `git status`, `git diff
  --numstat`, содержимое диффа четырёх файлов.
- Спека `spec.md` §5 (развёртывание) и §7 (этап 3) — сверка соответствия
  диффа и зафиксированного в плане отклонения §5.7.
- Логи приёмки (повторная выборочная сверка): build, юниты, prepare,
  интеграция, seed/mTLS, membership-поллинг и финал, host-порты, teardown и
  остатки. Канон `arch/` не менялся — сверка границ диффа.

## 3. Метод

Только чтение: `git rev-parse`/`git status --short`/`git diff`/`git diff
--numstat`/`git diff --name-only`, чтение правленных фрагментов плана §5.7,
чтение логов приёмки (включая `final-member-list.json`,
`telemetry/etcd-seed.log`). Ничего не запускалось: ни сборки, ни тестов, ни
docker-команд; единственный изменённый файл — этот отчёт.

## 4. Вердикт

**Принимается, замечаний нет.** Пункт N1 закрыт: и поллинг membership
(`check-members.py`, план §5.7), и финальный гейт трактуют отсутствие
`isLearner`/`IsLearner` как voting (`learner = value(...) is True`,
`assert not learner`), в обоих местах плана есть отметка об эквивалентной
трактовке, применённой на приёмке. Правка точечная — только §5.7, остальные
решения первого ревью не затронуты. Дифф кода/конфигов не изменился: тот же
HEAD `f0a51b7`, те же 4 файла, тот же numstat (AGENTS.md +9/−6, README.md
+6/−1, compose 0/−4, env 0/−5). Приёмка по логам зелёная (см. §5).

Критично — 0, Высокая — 0, Средняя — 0, Низкая — 0, NIT — 0.

## 5. Проверка по существу (повторная выборочная)

- **Правка N1.** `plan.md:435–437`: «В `etcdctl 3.5.21` поле `isLearner` при
  `false` опускается; отсутствие поля трактуется как voting (`false`). На
  приёмке используется эта же эквивалентная трактовка». Поллинг
  `plan.md:461–463`: комментарий + `learner = value(member, ("isLearner",
  "IsLearner")) is True` — отсутствие поля даёт `learner = False` (voting),
  член с `isLearner: true` отбрасывает состав (`return {}`). Финальный гейт
  `plan.md:543–545` (текст) и `plan.md:578–581` (та же формула +
  `assert not learner`). Обе ложнопадающие конструкции первого ревью
  (`learner is not False`, `assert learner is False`) заменены.
- **Точечность правки плана.** Сдвиг номеров строк согласован только с
  вставками §5.7: строка `check-members.py` 459 → 462 (+3 — текстовые вставки
  435–437), финальный ассерт 574 → 580 (+3 текст +1 комментарий скрипта +1
  текст финального гейта +1 развёрнутая строка ассерта). Другие разделы плана
  (§1–§4, §5.0–5.6, §5.8–§5.10, §6–§9) читаются в прежнем виде; отмеченная в
  первом ревью логика гейтов больше нигде не менялась (grep по `learner`
  даёт только указанные строки: 432, 436–437, 461–463, 543, 545, 578, 580).
- **Неизменность диффа этапа 3.** HEAD `f0a51b7` совпадает с первым ревью;
  `git diff --numstat` идентичен зафиксированному: 9/6 `AGENTS.md`, 6/1
  `README.md`, 0/4 `deploy/etcd/docker-compose.yml`, 0/5
  `deploy/etcd/etcd.env.example`. Повторным чтением диффа подтверждено:
  удалены только `ADVERTISED_HOST`/окно портов/`extra_hosts`, добавлены
  тексты README и AGENTS.md §3.3–§3.4 дословно; `src/**`, `arch/**`,
  `docker/etcdnode`, `deploy/tls/gen.sh` не тронуты. `docker-dir-clean.log`,
  `compose-no-host-publish-check.log`, оба негативных grep-лога — по 0 байт;
  `grep-host-docker-internal.log` — единственная разрешённая строка
  `etcd.env.example:36: ETCDNODE_DOCKER__HOSTS__0__NAME=host.docker.internal`.
- **Приёмка по логам (повторная сверка ключевых гейтов).** `build-release.log`
  — «Build succeeded», 0 Warning(s); юнит-серии 211/68/70/98/28 passed, все
  `Skipped: 0`; интеграция 39 passed / 0 skipped; `e2e-prepare.log` —
  `[PHASE]`-строки, «done in 8 s». `membership-poll-current-check.log` —
  «CONTINUE members={} seed_state='exited'» (отступление от старого плана,
  зафиксированное первым ревью); `final-member-list.json` — ровно 3 члена
  `etcd-node-1..3` с peer-URL `http://etcd-node-<k>:2380`, поля `isLearner`
  ни у кого нет (etcd 3.5.21 подтверждён `telemetry/etcd-seed.log`);
  `final-member-list-check.log` — «final member list gate passed» — финал
  действительно оценён эквивалентной трактовкой, как теперь записано в плане;
  `state-1/2/3-current.log` — `RUNNING`, `seed-state-current.log` — `exited`;
  `final-endpoint-health.log` — три «is healthy»;
  `no-host-ports-check.log` — 4 строки «no host ports»;
  `acceptance-failed.log` отсутствует. Residue: `residue-containers.log` —
  только `some-redis`/`some-postgres`; сети и тома с `datacluster`/`etcd-`
  отсутствуют. Все выводы первого ревью §5 воспроизводятся на тех же логах.

## 6. Проверка пунктов предыдущего ревью

| Пункт | Статус | Доказательство |
|---|---|---|
| N1 [Высокая] Гейты §5.7 плана ложнопадают: etcdctl опускает `isLearner` в JSON member list | **Закрыт** | Поллинг: `plan.md:461–463` — `learner = value(member, ("isLearner", "IsLearner")) is True` (отсутствие поля → voting); финальный гейт: `plan.md:578–581` — та же формула + `assert not learner`. Отметка об эквивалентной трактовке, применённой на приёмке: `plan.md:435–437` (поллинг) и `plan.md:543–545` (финал). Приёмка это подтверждает: `final-member-list.json` без `isLearner` у всех членов, `final-member-list-check.log` = «final member list gate passed» |

Прочих открытых пунктов предыдущее ревью не содержало; новые дефекты не
найдены (следующие номера не использованы).

## 7. Пункты

Отсутствуют: Критично — 0, Высокая — 0, Средняя — 0, Низкая — 0, NIT — 0.

## 8. Итог

Открытых пунктов: 0. План этапа 3 принят; дифф deploy/README/AGENTS
принимается; приёмка по логам пройдена, зафиксированное в первом ревью
отклонение §5.7 легализовано отметкой об эквивалентной трактовке
(`plan.md:435–437`, `plan.md:543–545`). Непроверяемо чтением: рантайм-поведение
вне зафиксированных логов (никакие команды при ревью не запускались).
